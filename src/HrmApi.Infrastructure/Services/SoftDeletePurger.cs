using System.Text;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Common;
using HrmApi.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace HrmApi.Infrastructure.Services;

/// <summary>
/// Xóa hẳn dòng đã xóa mềm. Không đụng tới hồ sơ nhân viên, hợp đồng, công, phép, lương, kỷ luật, tài khoản và nhật ký vì phải lưu lâu dài.
/// Dòng còn được bảng khác trỏ tới thì giữ lại, kể cả khi khóa ngoại cho xóa dây chuyền.
/// </summary>
public sealed class SoftDeletePurger(ApplicationDbContext context) : ISoftDeletePurger
{
    private static readonly HashSet<string> KeptGroups =
        ["Payroll", "Employee", "EmployeeMovement", "Contract", "Timekeeping", "Leave", "Discipline", "Permission", "AuditLog"];

    public async Task<IReadOnlyDictionary<string, int>> PurgeAsync(DateTime deletedBefore, CancellationToken cancellationToken = default)
    {
        List<(string Table, string Sql)> statements = context.Model.GetEntityTypes()
            .Where(x => typeof(BaseEntity).IsAssignableFrom(x.ClrType)
                && x.GetTableName() != null
                && !KeptGroups.Contains(x.ClrType.Namespace!.Split('.')[^1]))
            .Select(x => (x.GetTableName()!, BuildSql(x)))
            .ToList();

        Dictionary<string, int> deleted = [];
        int round;
        do
        {
            // Xóa bảng con xong thì bảng cha mới hết ràng buộc, nên lặp tới khi không còn gì để xóa
            round = 0;
            foreach ((string table, string sql) in statements)
            {
                int count = await context.Database.ExecuteSqlRawAsync(sql, [deletedBefore], cancellationToken);
                if (count > 0)
                {
                    deleted[table] = deleted.GetValueOrDefault(table) + count;
                    round += count;
                }
            }
        }
        while (round > 0);

        return deleted;
    }

    private static string BuildSql(IEntityType type)
    {
        StringBuilder sql = new();
        _ = sql.Append($"DELETE FROM \"{type.GetTableName()}\" t WHERE t.\"IsDeleted\" AND COALESCE(t.\"UpdatedAt\", t.\"CreatedAt\") < {{0}}");
        foreach (IForeignKey key in type.GetReferencingForeignKeys())
        {
            string child = key.DeclaringEntityType.GetTableName()!;
            string joins = string.Join(" AND ", key.Properties.Zip(key.PrincipalKey.Properties,
                (from, to) => $"c.\"{from.GetColumnName()}\" = t.\"{to.GetColumnName()}\""));
            _ = sql.Append($" AND NOT EXISTS (SELECT 1 FROM \"{child}\" c WHERE {joins})");
        }

        return sql.ToString();
    }
}
