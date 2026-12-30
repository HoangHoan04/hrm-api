namespace HrmApi.Application.Common.Interfaces
{
    public interface ISoftDeletePurger
    {
        /// <summary>Xóa hẳn dữ liệu đã xóa mềm trước mốc này. Trả về số dòng đã xóa theo tên bảng.</summary>
        Task<IReadOnlyDictionary<string, int>> PurgeAsync(DateTime deletedBefore, CancellationToken cancellationToken = default);
    }
}
