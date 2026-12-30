using Microsoft.EntityFrameworkCore;
using Npgsql;
using HrmApi.Application.Features.Core;
using HrmApi.Infrastructure.Persistence;

namespace HrmApi.Infrastructure.Services;

/// <summary>Chạy trong giao dịch chỉ đọc, có giới hạn thời gian.</summary>
public sealed class ReadOnlySql(ApplicationDbContext db) : IReadOnlySql
{
    private const int TimeoutSeconds = 9;

    public Task<List<Dictionary<string, object?>>> QueryAsync(string sql, IReadOnlyDictionary<string, object> parameters, CancellationToken ct) =>
        db.Database.CreateExecutionStrategy().ExecuteAsync(async () =>
        {
            await db.Database.OpenConnectionAsync(ct);
            try
            {
                var connection = (NpgsqlConnection)db.Database.GetDbConnection();
                await using var transaction = await connection.BeginTransactionAsync(ct);
                await using (var readOnly = new NpgsqlCommand($"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{TimeoutSeconds}s'", connection, transaction))
                {
                    await readOnly.ExecuteNonQueryAsync(ct);
                }

                await using var command = new NpgsqlCommand(sql, connection, transaction);
                foreach (var (name, value) in parameters)
                {
                    command.Parameters.AddWithValue(name, value);
                }

                var rows = new List<Dictionary<string, object?>>();
                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    rows.Add(Enumerable.Range(0, reader.FieldCount).ToDictionary(reader.GetName, i => reader.IsDBNull(i) ? null : reader.GetFieldType(i) == typeof(DateOnly)
                        || reader.GetDataTypeName(i) == "date" ? reader.GetFieldValue<DateOnly>(i) : reader.GetValue(i)));
                }

                return rows;
            }
            finally
            {
                await db.Database.CloseConnectionAsync();
            }
        });
}
