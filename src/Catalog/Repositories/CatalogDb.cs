using System;
using System.Collections.Generic;
using ANcadXDataLuaWeb.Shared;
using Microsoft.Data.Sqlite;

namespace ANcadXDataLuaWeb.Catalog;

internal sealed class CatalogDb : IDisposable
{
    private readonly SqliteConnection connection;
    private readonly SqliteTransaction transaction;

    public CatalogDb(string path, bool write = false)
    {
        connection = new SqliteConnection(new SqliteConnectionStringBuilder {
            DataSource = path, Mode = write ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            ForeignKeys = true, Pooling = false, DefaultTimeout = 2
        }.ToString());
        try
        {
            connection.Open();
            transaction = connection.BeginTransaction(deferred: !write);
        }
        catch { connection.Dispose(); throw; }
    }

    private SqliteCommand Command(string sql, object[] values)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        for (int i = 0; i < values.Length; i++)
            cmd.Parameters.AddWithValue("$" + i, values[i] ?? DBNull.Value);
        return cmd;
    }

    public Metadata[] Rows(string sql, params object[] values)
    {
        using var cmd = Command(sql, values);
        using var reader = cmd.ExecuteReader();
        var rows = new List<Metadata>();
        while (reader.Read())
        {
            var row = new Metadata();
            for (int i = 0; i < reader.FieldCount; i++)
                row.Add(reader.GetName(i), reader.IsDBNull(i) ? null : reader.GetValue(i));
            rows.Add(row);
        }
        return rows.ToArray();
    }

    public int Execute(string sql, params object[] values)
    {
        using var cmd = Command(sql, values);
        return cmd.ExecuteNonQuery();
    }

    public void Commit() => transaction.Commit();
    public void Dispose()
    {
        transaction?.Dispose();
        connection.Dispose();
    }
}
