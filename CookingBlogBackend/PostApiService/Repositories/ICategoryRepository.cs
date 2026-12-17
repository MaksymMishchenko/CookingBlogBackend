namespace PostApiService.Repositories
{
    public interface ICategoryRepository : IRepository<Category>
    {
        Task<string?> GetNameBySlugAsync(string? slug, CancellationToken ct);

        Task<string?> GetNameByIdAsync(int? id, CancellationToken ct);

        Task<string?> GetSlugByIdAsync(int? id, CancellationToken ct = default);
    }
}
