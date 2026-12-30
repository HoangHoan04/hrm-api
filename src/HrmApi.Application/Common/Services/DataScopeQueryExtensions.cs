using HrmApi.Application.Common.Constants;
using HrmApi.Application.Common.Interfaces;
using HrmApi.Domain.Entities.Contract;
using HrmApi.Domain.Entities.Employee;
using HrmApi.Domain.Entities.EmployeeMovement;
using HrmApi.Domain.Entities.Organization;
using Microsoft.EntityFrameworkCore;
using System.Linq.Expressions;

namespace HrmApi.Application.Common.Services
{
    public static class DataScopeQueryExtensions
    {
        public static async Task<IQueryable<EmployeeEntity>> ApplyEmployeeDataScopeAsync(
            this IQueryable<EmployeeEntity> query,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            string scope = await dataScope.GetEffectiveScopeAsync(permissionCode, cancellationToken);
            if (scope == DataScopes.All)
            {
                return query;
            }

            DataScopeActor actor = await dataScope.GetActorAsync(cancellationToken);

            return scope switch
            {
                DataScopes.Branch when actor.BranchId.HasValue
                    => query.Where(x => x.BranchId == actor.BranchId),
                DataScopes.Branch when actor.CompanyId.HasValue
                    => query.Where(x => x.CompanyId == actor.CompanyId && x.BranchId == null),
                DataScopes.Department when actor.DepartmentId.HasValue
                    => query.Where(x => x.DepartmentId == actor.DepartmentId),
                DataScopes.Department when actor.BranchId.HasValue
                    => query.Where(x => x.BranchId == actor.BranchId),
                DataScopes.Own when actor.EmployeeId.HasValue
                    => query.Where(x => x.Id == actor.EmployeeId),
                _ => query.Where(_ => false),
            };
        }

        public static async Task<IQueryable<DepartmentEntity>> ApplyDepartmentDataScopeAsync(
            this IQueryable<DepartmentEntity> query,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            string scope = await dataScope.GetEffectiveScopeAsync(permissionCode, cancellationToken);
            if (scope == DataScopes.All)
            {
                return query;
            }

            DataScopeActor actor = await dataScope.GetActorAsync(cancellationToken);

            return scope switch
            {
                DataScopes.Branch when actor.BranchId.HasValue
                    => query.Where(x => x.BranchId == actor.BranchId),
                DataScopes.Branch when actor.CompanyId.HasValue
                    => query.Where(x => x.CompanyId == actor.CompanyId && x.BranchId == null),
                DataScopes.Department when actor.DepartmentId.HasValue
                    => query.Where(x => x.Id == actor.DepartmentId || x.ParentDepartmentId == actor.DepartmentId),
                DataScopes.Own when actor.EmployeeId.HasValue
                    => query.Where(x => x.ManagerId == actor.EmployeeId || x.DeputyManagerId == actor.EmployeeId),
                _ => query.Where(_ => false),
            };
        }

        public static async Task<IQueryable<BranchEntity>> ApplyBranchDataScopeAsync(
            this IQueryable<BranchEntity> query,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            string scope = await dataScope.GetEffectiveScopeAsync(permissionCode, cancellationToken);
            if (scope == DataScopes.All)
            {
                return query;
            }

            DataScopeActor actor = await dataScope.GetActorAsync(cancellationToken);

            return scope switch
            {
                DataScopes.Branch or DataScopes.Department when actor.BranchId.HasValue
                    => query.Where(x => x.Id == actor.BranchId || x.ParentBranchId == actor.BranchId),
                DataScopes.Branch when actor.CompanyId.HasValue && !actor.BranchId.HasValue
                    => query.Where(x => x.CompanyId == actor.CompanyId),
                DataScopes.Own when actor.EmployeeId.HasValue
                    => query.Where(x => x.ManagerId == actor.EmployeeId),
                _ => query.Where(_ => false),
            };
        }

        public static async Task<IQueryable<ContractEntity>> ApplyContractDataScopeAsync(
            this IQueryable<ContractEntity> query,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            string scope = await dataScope.GetEffectiveScopeAsync(permissionCode, cancellationToken);
            if (scope == DataScopes.All)
            {
                return query;
            }

            DataScopeActor actor = await dataScope.GetActorAsync(cancellationToken);

            return scope switch
            {
                DataScopes.Branch when actor.BranchId.HasValue
                    => query.Where(x => x.BranchId == actor.BranchId),
                DataScopes.Branch when actor.CompanyId.HasValue
                    => query.Where(x => x.CompanyId == actor.CompanyId && x.BranchId == null),
                DataScopes.Department when actor.DepartmentId.HasValue
                    => query.Where(x => x.DepartmentId == actor.DepartmentId),
                DataScopes.Department when actor.BranchId.HasValue
                    => query.Where(x => x.BranchId == actor.BranchId),
                DataScopes.Own when actor.EmployeeId.HasValue
                    => query.Where(x => x.EmployeeId == actor.EmployeeId),
                _ => query.Where(_ => false),
            };
        }


        public static async Task<bool> CanViewEmployeeAsync(
            this IApplicationDbContext context,
            Guid employeeId,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            IQueryable<EmployeeEntity> visible = await context.EmployeeEntities.AsNoTracking()
                .ApplyOwnerDataScopeAsync(x => x.Id, context, dataScope, permissionCode, cancellationToken);
            return await visible.AnyAsync(x => x.Id == employeeId, cancellationToken);
        }

        /// <summary>Giữ lại bản ghi của những nhân viên mà người dùng được xem theo phạm vi dữ liệu của quyền.</summary>
        public static async Task<IQueryable<T>> ApplyOwnerDataScopeAsync<T>(
            this IQueryable<T> query,
            Expression<Func<T, Guid>> employeeId,
            IApplicationDbContext context,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            if (await dataScope.GetEffectiveScopeAsync(permissionCode, cancellationToken) == DataScopes.All)
            {
                return query;
            }

            Guid? actorId = (await dataScope.GetActorAsync(cancellationToken)).EmployeeId;
            bool managesOthers = await dataScope.GetEffectiveScopeAsync(permissionCode, cancellationToken) != DataScopes.Own;
            IQueryable<Guid> scoped = (await context.EmployeeEntities.ApplyEmployeeDataScopeAsync(dataScope, permissionCode, cancellationToken))
                .Select(x => x.Id);

            // Người quản lý xem được cấp dưới trực tiếp và nhân viên phòng mình phụ trách, dù hồ sơ của họ nằm ở phòng khác
            IQueryable<Guid> visible = context.EmployeeEntities
                .Where(x => scoped.Contains(x.Id) || x.Id == actorId
                    || (managesOthers && actorId != null && (x.DirectManagerId == actorId
                        || context.DepartmentEntities.Any(d => d.Id == x.DepartmentId && !d.IsDeleted && (d.ManagerId == actorId || d.DeputyManagerId == actorId)))))
                .Select(x => x.Id);
            MethodCallExpression contains = Expression.Call(
                typeof(Queryable), nameof(Queryable.Contains), [typeof(Guid)], visible.Expression, employeeId.Body);
            return query.Where(Expression.Lambda<Func<T, bool>>(contains, employeeId.Parameters));
        }

        public static async Task<IQueryable<TransferEmployeeEntity>> ApplyTransferEmployeeDataScopeAsync(
            this IQueryable<TransferEmployeeEntity> query,
            IQueryable<EmployeeEntity> employees,
            IDataScopeService dataScope,
            string permissionCode,
            CancellationToken cancellationToken = default)
        {
            IQueryable<EmployeeEntity> scopedEmployees = await employees.ApplyEmployeeDataScopeAsync(
                dataScope, permissionCode, cancellationToken);
            return query.Where(x => scopedEmployees.Select(e => e.Id).Contains(x.EmployeeId));
        }
    }
}
