using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace OpenFairway.Mods;

/// <summary>The balance, what was bought or handed out, and the last golfer level that was paid for. One small
/// file, written whole each time and swapped in, so a crash cannot leave half of it.</summary>
internal sealed class Wallet
{
    private const string FileName = "wallet.json";

    public long Balance { get; set; }

    /// <summary>The highest golfer level that has been paid for. A golfer starts at level 1, which pays nothing.</summary>
    public int Level { get; set; } = 1;

    /// <summary>Store ids of the items that are owned.</summary>
    public List<string> Owned { get; set; } = new();

    private string _path = "";

    internal static Wallet Load(string directory)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, FileName);
        var wallet = new Wallet();
        if (File.Exists(path))
        {
            wallet = JsonSerializer.Deserialize<Wallet>(File.ReadAllText(path)) ?? throw new JsonException("the file is empty");
            if (wallet.Balance < 0 || wallet.Level < 1 || wallet.Owned == null) throw new JsonException("the file holds values that cannot be");
        }
        wallet._path = path;
        return wallet;
    }

    internal void Spend(long cost, string id)
    {
        if (cost > Balance) throw new InvalidOperationException("the balance does not cover it");
        var owned = new List<string>(Owned);
        if (!owned.Contains(id)) owned.Add(id);
        Commit(Balance - cost, Level, owned);
    }

    internal void Pay(long amount, int level, IEnumerable<string> items)
    {
        var owned = new List<string>(Owned);
        foreach (var id in items) if (!owned.Contains(id)) owned.Add(id);
        Commit(checked(Balance + amount), level, owned);
    }

    /// <summary>Writes first, then changes what is in memory: what the game is told always matches the file.</summary>
    private void Commit(long balance, int level, List<string> owned)
    {
        var next = new Wallet { Balance = balance, Level = level, Owned = owned };
        var temp = _path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(next, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(temp, _path, true);
        Balance = balance;
        Level = level;
        Owned = owned;
    }
}
