using Microsoft.Data.Sqlite;

namespace BusinessDataManagement;

internal sealed class Store
{
    private readonly string connection;
    private readonly string identity;
    private readonly Lock reading = new();
    private (Book Book, long Version)? latest;
    internal Catalog Catalog { get; }

    internal Store(string path)
    {
        connection = new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, DefaultTimeout = 2 }.ToString();
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS revision (id INTEGER PRIMARY KEY CHECK(id=1), version INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS products (id INTEGER PRIMARY KEY, name TEXT NOT NULL,
                category INTEGER NOT NULL CHECK(category BETWEEN 0 AND 4),
                cents INTEGER NOT NULL CHECK(cents BETWEEN 1 AND 100000),
                stock INTEGER NOT NULL CHECK(stock BETWEEN 0 AND 100));
            CREATE TABLE IF NOT EXISTS orders (id INTEGER PRIMARY KEY, data TEXT NOT NULL);
            INSERT OR IGNORE INTO revision VALUES (1,0);
            CREATE TABLE IF NOT EXISTS database_id (id INTEGER PRIMARY KEY CHECK(id=1), token TEXT NOT NULL);
            INSERT OR IGNORE INTO database_id VALUES (1,lower(hex(randomblob(16))));
            """;
        cmd.ExecuteNonQuery();
        cmd.CommandText = "SELECT token FROM database_id WHERE id=1";
        identity = (string)cmd.ExecuteScalar()!;
        cmd.CommandText = "SELECT count(*) FROM products";
        if ((long)cmd.ExecuteScalar()! == 0) Seed(cmd);
        cmd.CommandText = "SELECT * FROM products ORDER BY id";
        var products = new List<Product>(Catalog.Size);
        using (var rows = cmd.ExecuteReader())
        {
            while (rows.Read())
                products.Add(new(rows.GetInt32(0), rows.GetString(1), rows.GetInt32(2), rows.GetInt32(3), rows.GetInt32(4)));
        }
        tx.Commit();
        Catalog = new([.. products]);
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(connection);
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    private static void Seed(SqliteCommand cmd)
    {
        string[] kinds = ["Notebook", "File box", "Ruler", "Desk lamp", "Daypack",
            "Pen set", "Organizer", "Scissors", "Reading light", "Carry case"];
        string[] finishes = ["Slate", "Ocean", "Clay", "Sand", "Moss", "Pearl", "Ink"];
        cmd.CommandText = "INSERT INTO products VALUES ($id, $name, $category, $price, $stock)";
        var id = cmd.Parameters.Add("$id", SqliteType.Integer);
        var name = cmd.Parameters.Add("$name", SqliteType.Text);
        var group = cmd.Parameters.Add("$category", SqliteType.Integer);
        var price = cmd.Parameters.Add("$price", SqliteType.Integer);
        var stock = cmd.Parameters.Add("$stock", SqliteType.Integer);
        cmd.Prepare();
        for (int i = 0; i < Catalog.Size; i++)
        {
            id.Value = i + 1;
            name.Value = $"{kinds[i % kinds.Length]} · {finishes[i / kinds.Length % finishes.Length]} {i / 70 + 1:D4}";
            group.Value = i % Catalog.Groups.Length;
            price.Value = 395 + i * 89 % 14500;
            stock.Value = (40 + i * 31) % 101;
            cmd.ExecuteNonQuery();
        }
        cmd.Parameters.Clear();
    }

    private long Revision(SqliteCommand cmd)
    {
        cmd.CommandText = "SELECT version FROM revision WHERE id=1 AND (SELECT token FROM database_id WHERE id=1)=$token";
        cmd.Parameters.AddWithValue("$token", identity);
        return cmd.ExecuteScalar() is long version ? version : throw new InvalidDataException("Database replaced. Restart the app.");
    }

    // One immutable book per revision. A different app process still invalidates it via SQLite.
    // Read revision and orders in a single transaction, including after a cache miss.
    internal (Book, long) Read(out int fetched, bool force = false)
    {
        lock (reading)
        {
            using var db = Open();
            using var tx = db.BeginTransaction(deferred: true);
            using var cmd = db.CreateCommand();
            cmd.Transaction = tx;
            long version = Revision(cmd);
            fetched = 0;
            if (!force && latest is { } saved && saved.Version == version) return saved;
            cmd.Parameters.Clear();
            cmd.CommandText = "SELECT id, data FROM orders ORDER BY id";
            using var reader = cmd.ExecuteReader();
            var current = Book.Empty;
            while (reader.Read())
            {
                fetched++;
                long key = reader.GetInt64(0);
                current = Wire.Append(current, Catalog, version, key, reader.GetString(1));
            }
            latest = (current, version);
            return (current, version);
        }
    }

    internal bool IsCurrent(long version)
    {
        using var db = Open();
        using var cmd = db.CreateCommand();
        return Revision(cmd) == version;
    }

    internal bool Write(long version, long key, Book next)
    {
        using var db = Open();
        using var tx = db.BeginTransaction();
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE revision SET version=version+1 WHERE id=1 AND version=$expected " +
            "AND (SELECT token FROM database_id WHERE id=1)=$token";
        cmd.Parameters.AddWithValue("$token", identity);
        cmd.Parameters.AddWithValue("$expected", version);
        if (cmd.ExecuteNonQuery() != 1) return false;
        cmd.Parameters.Clear();
        cmd.Parameters.AddWithValue("$id", key);
        cmd.CommandText = "DELETE FROM orders WHERE id=$id";
        if (next.Orders.TryGetValue(key, out var order))
        {
            cmd.CommandText = "INSERT OR REPLACE INTO orders VALUES ($id,$data)";
            cmd.Parameters.AddWithValue("$data", Wire.Encode(order));
        }
        if (cmd.ExecuteNonQuery() != 1) return false;
        tx.Commit();
        lock (reading)
            if (latest is null || latest.Value.Version <= version) latest = (next, version + 1);
        return true;
    }

    // Microsoft.Data.Sqlite executes synchronously. Do not offload these calls to a worker thread.
    internal (Book, long) Initial() => Read(out _);
    internal ValueTask<(Book, long)> ReloadAsync() => new(Read(out _));
    internal ValueTask<bool> IsCurrentAsync(long version) => new(IsCurrent(version));
    internal ValueTask<bool> WriteAsync(long version, long key, Book next) => new(Write(version, key, next));
    internal static bool Unavailable(Exception error) => error is SqliteException;
}

// Keep the synchronous Server checks and timing harness on their original execution path.
internal sealed partial class Ledger
{
    internal string? Save(long id, Draft draft) => SaveAsync(id, draft).Result;
    internal string? Delete(long id) => DeleteAsync(id).Result;
    internal string? Reload(long id) => ReloadAsync(id).Result;
    internal string? Move(int delta) => MoveAsync(delta).Result;
}
